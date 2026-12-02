# frozen_string_literal: true

module ProjektniBiro
  module SiteDesignPro
    # The 3D model of a traffic sign with the height and plate size its element asks for. The sign's own model
    # (Assets/Traffic/road.traffic_sign/znakovi/<id>.skp) is used as it is when nothing differs; otherwise a copy is
    # made once per sign and dimensions (definition "<sign> h.. b.. w.. v..") in which the plate is lifted and scaled
    # and the post stretched (TrafficSigns::Stretch). Nested groups and components of the copy are made unique, so
    # the original model and other sizes are not touched.
    module SignModels
      module_function

      def definition(model, element)
        path = TrafficSigns.model_path(element)
        return nil unless path

        base = model.definitions.load(path)
        sign = TrafficSigns.find(element.text(TrafficSigns::PARAM))
        target = TrafficSigns.target(element)
        return base unless sign && target

        stretch = TrafficSigns::Stretch.for(sign, target, points(base.entities, Geom::Transformation.new))
        return base unless stretch

        name = "VU znak #{stretch.key}"
        found = model.definitions[name]
        return found if found && found.valid? && found.entities.length.positive?

        defn = model.definitions.add(name)
        defn.description = sign['name'].to_s
        inst = defn.entities.add_instance(base, Geom::Transformation.new)
        # make_unique copies only a definition with more than one instance: a second, temporary one makes sure the
        # sign's own model is never changed
        spare = defn.entities.add_instance(base, Geom::Transformation.new)
        inst.make_unique
        spare.erase!
        adjust(inst.definition.entities, inst.transformation, stretch)
        defn
      end

      # Every vertex of the model in model coordinates (metres).
      def points(entities, tr, out = [])
        entities.grep(Sketchup::Edge).flat_map(&:vertices).uniq.each { |v| out << to_m(tr * v.position) }
        entities.each do |e|
          next unless e.is_a?(Sketchup::Group) || e.is_a?(Sketchup::ComponentInstance)

          points(e.definition.entities, tr * e.transformation, out)
        end
        out
      end

      # Moves the vertices of every (now own) level of the copy.
      def adjust(entities, tr, stretch)
        entities.to_a.each do |e|
          next unless e.is_a?(Sketchup::Group) || e.is_a?(Sketchup::ComponentInstance)

          e.make_unique
          adjust(e.definition.entities, tr * e.transformation, stretch)
        end
        verts = entities.grep(Sketchup::Edge).flat_map(&:vertices).uniq
        return if verts.empty?

        inv = tr.inverse
        vectors = verts.map do |v|
          world = tr * v.position
          q = stretch.map(to_m(world))
          (inv * Geom::Point3d.new(Units.m_to_in(q[0]), Units.m_to_in(q[1]), Units.m_to_in(q[2]))) - v.position
        end
        entities.transform_by_vectors(verts, vectors)
      end

      def to_m(p)
        [Units.in_to_m(p.x), Units.in_to_m(p.y), Units.in_to_m(p.z)]
      end
    end
  end
end
