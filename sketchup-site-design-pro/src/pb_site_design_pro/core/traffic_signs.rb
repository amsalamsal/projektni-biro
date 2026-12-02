# frozen_string_literal: true

require 'json'

module ProjektniBiro
  module SiteDesignPro
    # Traffic signs: an element of type road.traffic_sign carries the chosen sign in the parameter signCode, and
    # the sign's own 3D model (from the user's SketchUp sign set) is the component
    # Assets/Traffic/road.traffic_sign/znakovi/<signCode>.skp, with the insertion point at the foot of the post and
    # the face readable from local -Y (as the sign_post builder). The list of signs is shared/catalog/traffic-signs.json.
    module TrafficSigns
      TYPE_ID = 'road.traffic_sign'
      PARAM = 'signCode'
      NONE = 'none'
      FOLDER = 'Znakovi'

      # The signs (id, name, group, height, front view) from shared/catalog/traffic-signs.json, without the faces.
      def self.catalogue(catalog_dir = CatalogFiles.default_dir)
        @catalogue ||= {}
        @catalogue[catalog_dir] ||= begin
          data = JSON.parse(File.read(File.join(catalog_dir, 'traffic-signs.json'), encoding: 'UTF-8'))
          { 'groups' => data['groups'] || [], 'signs' => (data['signs'] || []).map { |s| s.reject { |k, _| k == 'layers' } } }
        rescue Errno::ENOENT, JSON::ParserError
          { 'groups' => [], 'signs' => [] }
        end
      end

      # Dimensions the element asks for (metres), each taken from the element when it sets it, otherwise from the
      # sign's own model: overall height, lower edge of the plate, plate width and height.
      def self.target(element, catalog_dir = CatalogFiles.default_dir)
        sign = find(element.text(PARAM, NONE), catalog_dir)
        return nil unless sign

        own = own_dimensions(sign)
        own.keys.to_h { |k| [k, element.given?(k) ? element.num(k, own[k]) : own[k]] }
      end

      def self.find(id, catalog_dir = CatalogFiles.default_dir)
        catalogue(catalog_dir)['signs'].find { |s| s['id'] == id }
      end

      # The sign's model as it is: the values written into the parameters when the sign is chosen.
      def self.own_dimensions(sign)
        f = sign['face'] || {}
        { 'postHeight' => sign['height'].to_f, 'plateBottom' => f['bottom'].to_f / 1000.0,
          'plateWidth' => (f['right'].to_f - f['left'].to_f) / 1000.0, 'plateHeight' => (f['top'].to_f - f['bottom'].to_f) / 1000.0 }
      end

      # Parameters for a sign chosen in the SketchUp library: its own dimensions where the person did not set them.
      def self.fill(params, catalog_dir = CatalogFiles.default_dir)
        sign = find(params[PARAM], catalog_dir)
        return params unless sign

        own_dimensions(sign).transform_values { |v| v.round(3) }.merge(params)
      end

      # How the points of a sign model move to give it the asked height and plate size. Points are metres in the
      # model (x across the sign from the post axis, y towards the back, z up from the foot of the post). The plate
      # (everything from its lower edge up) is lifted and scaled; what is below it (the post and its foot) stays, so
      # the post stretches with the plate. The post keeps its thickness: points of the post within the plate height
      # are not scaled across.
      class Stretch
        EPS = 0.005

        attr_reader :key

        # nil when the model already has the asked dimensions.
        def self.for(sign, target, points)
          own = TrafficSigns.own_dimensions(sign)
          return nil if own.all? { |k, v| (target[k].to_f - v).abs < 0.001 }

          new(sign, own, target, points)
        end

        def initialize(sign, own, target, points)
          f = sign['face']
          @bottom = own['plateBottom']
          @cx = (f['left'].to_f + f['right'].to_f) / 2000.0
          @sx = own['plateWidth'] > 1e-6 ? target['plateWidth'] / own['plateWidth'] : 1.0
          @sz = own['plateHeight'] > 1e-6 ? target['plateHeight'] / own['plateHeight'] : 1.0
          # the person changes either the plate's lower edge or the height of the whole sign
          lift = (target['plateBottom'] - own['plateBottom']).abs > 0.001 ? target['plateBottom'] - own['plateBottom'] : target['postHeight'] - own['postHeight']
          fixed = points.select { |p| p[2] < @bottom - EPS }
          # the plate cannot go into the part that stays (the foot of the post)
          lowest = fixed.empty? ? 0.0 : fixed.map { |p| p[2] }.max + 0.05
          @new_bottom = [@bottom + lift, lowest].max
          @posts = clusters(fixed.map { |p| p[0] })
          plate = points.reject { |p| p[2] < @bottom - EPS }
          @front = plate.empty? ? 0.0 : plate.map { |p| p[1] }.min
          @key = format('%s h%d b%d w%d v%d', sign['id'], (target['postHeight'] * 1000).round, (@new_bottom * 1000).round,
                        (target['plateWidth'] * 1000).round, (target['plateHeight'] * 1000).round)
        end

        def map(p)
          x, y, z = p
          return [x, y, z] if z < @bottom - EPS

          post = @posts.any? { |a, b| x >= a - 0.002 && x <= b + 0.002 } && y > @front + 0.003
          [post ? x : @cx + ((x - @cx) * @sx), y, @new_bottom + ((z - @bottom) * @sz)]
        end

        private

        # x ranges of the post(s): values closer than 2 cm belong to the same post
        def clusters(xs)
          xs.sort.each_with_object([]) do |x, acc|
            if acc.empty? || x - acc.last[1] > 0.02
              acc << [x, x]
            else
              acc.last[1] = x
            end
          end
        end
      end

      # Library key of one sign in the 3D model library (several entries share the element type).
      def self.key(id)
        "#{TYPE_ID}:#{id}"
      end

      # Adds the signs to the index of the 3D model library as their own category, one entry per sign with its
      # picture and model; in_model counts placed signs by key. Inserting an entry places road.traffic_sign with
      # signCode = the sign.
      def self.add_to_index(index, in_model = {}, catalog_dir = CatalogFiles.default_dir)
        cat = catalogue(catalog_dir)
        return index if cat['signs'].empty?

        groups = cat['groups'].to_h { |g| [g['id'], g['name']] }
        base = (index['assets'] || []).find { |a| a['assetId'] == TYPE_ID } || {}
        signs = cat['signs'].map do |s|
          f = s['face'] || {}
          base.merge('assetId' => TYPE_ID, 'key' => key(s['id']), 'sign' => s['id'], 'name' => s['name'], 'nameEn' => s['name'],
                     'folder' => FOLDER, 'category' => 'Saobraćajni znakovi', 'subcategory' => groups[s['group']] || s['group'],
                     'geometry' => 'point', 'kind' => 'custom',
                     'dimensions' => { 'x' => ((f['right'].to_f - f['left'].to_f) / 1000.0).round(3), 'y' => 0.1, 'z' => s['height'].to_f },
                     'preview' => "../../../Assets/Traffic/#{TYPE_ID}/znakovi/#{s['id']}.svg",
                     'signParams' => own_dimensions(s).transform_values { |v| v.round(3) },
                     'source' => 'vlastiti SketchUp modeli znakova', 'inModel' => in_model[key(s['id'])] || 0,
                     'hasModel' => File.file?(File.join(dir, "#{s['id']}.skp")))
        end
        index.merge('folders' => (index['folders'] || []) + [{ 'id' => FOLDER, 'name' => 'Saobraćajni znakovi', 'nameEn' => 'Traffic signs', 'count' => signs.length }],
                    'assets' => (index['assets'] || []) + signs)
      end

      def self.dir
        File.expand_path('../Assets/Traffic/road.traffic_sign/znakovi', __dir__)
      end

      # The sign model for an element, or nil (another type, no sign chosen, or a sign this version does not have).
      def self.model_path(element)
        return nil unless element.type_id == TYPE_ID && element.kind == 'point'

        id = element.text(PARAM, NONE).to_s
        return nil if id.empty? || id == NONE || id !~ /\A[a-z0-9-]+\z/

        path = File.join(dir, "#{id}.skp")
        File.file?(path) ? path : nil
      end
    end
  end
end
